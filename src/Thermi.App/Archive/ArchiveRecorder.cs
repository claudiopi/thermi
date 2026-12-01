using System.Security.Cryptography;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using Thermi.Core.Archive;
using Thermi.Core.Sensors;
using Thermi.Core.Settings;

namespace Thermi.App.Archive;

/// <summary>
/// What the overlay feeds the archive (<c>docs/adr/0031-the-history-is-the-persons-own.md</c>): each reading and tick, from
/// any thread, which only add to the minute in progress, and the minutes they close, which a task of its own appends, so a
/// slow disk never holds a paint or a reading. As the recording starts and each hour, the same task rolls hours up and drops old
/// files, with the history on or off.
/// </summary>
internal sealed partial class ArchiveRecorder : IAsyncDisposable
{
    private static readonly TimeSpan Maintained = TimeSpan.FromHours(1);

    private readonly ArchiveStore _store;
    private readonly TimeProvider _time;
    private readonly ILogger _log;
    private readonly MinuteBook _book;
    private readonly Channel<ArchiveRecord?> _work = Channel.CreateUnbounded<ArchiveRecord?>(new UnboundedChannelOptions { SingleReader = true });
    private readonly string _session = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(4));
    private readonly SessionFile _file = new();
    private readonly Task _writing;

    // The session's file is written by the task, and by the end of a session on the loop, never both at once.
    private readonly Lock _writes = new();

    // The minute in progress, which a reading and a tick may reach from threads of their own.
    private readonly Lock _minute = new();
    private readonly bool _ready;
    private DateTimeOffset _maintained;

    public ArchiveRecorder(ArchiveStore store, TimeProvider time, ILogger log, bool raised)
    {
        (_store, _time, _log) = (store, time, log);
        _book = new MinuteBook(time);
        _ready = ArchiveFolder.Ready(store.Folder, raised);
        if (!_ready)
        {
            NotReady(_log, store.Folder);
        }

        _maintained = time.GetUtcNow();
        _writing = _ready ? Task.Run(WriteAsync) : Task.CompletedTask;
        _work.Writer.TryWrite(null);
    }

    /// <summary>The person's own recorder, into their folder.</summary>
    public static ArchiveRecorder ForPerson(TimeProvider time, ILoggerFactory logs) =>
        new(new ArchiveStore(ArchiveFolder.Default, time), time, logs.CreateLogger<ArchiveRecorder>(), Environment.IsPrivilegedProcess);

    /// <summary>One reading of the overlay's, with the settings it showed it by: nothing is kept while the history is off.</summary>
    public void Record(ThermiConfig config, Snapshot? snapshot)
    {
        lock (_minute)
        {
            if (!_ready || config.History == HistoryMode.Off)
            {
                _book.Forget();
                Hand(null);
                return;
            }

            Hand(snapshot is null ? _book.Tick() : _book.Add(MinuteBook.ReadingsOf(snapshot)));
        }
    }

    /// <summary>The overlay's tick: a minute the clock has left is written though no reading came, as after a sleep.</summary>
    public void Tick()
    {
        lock (_minute)
        {
            Hand(_ready ? _book.Tick() : null);
        }
    }

    /// <summary>
    /// Writes the minute in progress at once, on the caller's thread, as Windows ends the session: the process is ended as
    /// soon as the overlay's loop answers, with no time for the task.
    /// </summary>
    public void End()
    {
        ArchiveRecord? minute;
        lock (_minute)
        {
            minute = _ready ? _book.End() : null;
        }

        if (minute is null)
        {
            return;
        }

        try
        {
            Append(minute);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            WriteFailed(_log, ex);
        }
    }

    /// <summary>Waits for every write, then writes the minute in progress, as the overlay ends.</summary>
    public async ValueTask DisposeAsync()
    {
        _work.Writer.TryComplete();
#pragma warning disable VSTHRD003 // The writing task is this recorder's own, started in its constructor, and ends once its queue is complete.
        await _writing.ConfigureAwait(false);
#pragma warning restore VSTHRD003
        End();
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "The history is not kept: {Folder} is not the person's own folder, or thermi runs raised")]
    private static partial void NotReady(ILogger logger, string folder);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The history could not write a minute")]
    private static partial void WriteFailed(ILogger logger, Exception exception);

    private void Hand(ArchiveRecord? minute)
    {
        if (minute is not null)
        {
            _work.Writer.TryWrite(minute);
        }

        if (_time.GetUtcNow() - _maintained >= Maintained)
        {
            _maintained = _time.GetUtcNow();
            _work.Writer.TryWrite(null);
        }
    }

    // A null is the hourly roll-up and drop; anything else, a minute to append, unless a clear came after it began.
    private async Task WriteAsync()
    {
        await foreach (var minute in _work.Reader.ReadAllAsync().ConfigureAwait(false))
        {
            try
            {
                if (minute is null)
                {
                    await _store.UnderLockAsync(() => { _store.RollUp(); _store.Drop(); }, CancellationToken.None).ConfigureAwait(false);
                }
                else
                {
                    Append(minute);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                WriteFailed(_log, ex);
            }
        }
    }

    private void Append(ArchiveRecord minute)
    {
        lock (_writes)
        {
            if (_store.ClearedAt() is not { } cleared || minute.Start >= cleared)
            {
                _store.AppendMinute(minute, _session, _file);
            }
        }
    }
}
