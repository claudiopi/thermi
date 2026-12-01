using System.Security.Cryptography;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using Thermi.Core.Archive;
using Thermi.Core.Sensors;
using Thermi.Core.Settings;

namespace Thermi.App.Archive;

/// <summary>
/// What the overlay's host feeds the archive (<c>docs/adr/0031-the-history-is-the-persons-own.md</c>): each reading and
/// tick on its loop, which only add to the minute in progress, and the minutes they close, which a task of its own appends,
/// so a slow disk never holds a paint. As the recording starts and each hour, the same task rolls hours up and drops old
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
    private readonly bool _ready;
    private DateTimeOffset _maintained;

    public ArchiveRecorder(ArchiveStore store, TimeProvider time, ILogger log)
    {
        (_store, _time, _log) = (store, time, log);
        _book = new MinuteBook(time);
        _ready = ArchiveFolder.Ready(store.Folder);
        if (!_ready)
        {
            NotReady(_log, store.Folder);
        }

        _maintained = time.GetUtcNow();
        _writing = _ready ? Task.Run(WriteAsync) : Task.CompletedTask;
        _work.Writer.TryWrite(null);
    }

    /// <summary>One reading of the overlay's, with the settings it showed it by: nothing is kept while the history is off.</summary>
    public void Record(ThermiConfig config, Snapshot? snapshot)
    {
        if (!_ready || config.History == HistoryMode.Off)
        {
            _book.Forget();
            Hand(null);
            return;
        }

        Hand(snapshot is null ? _book.Tick() : _book.Add(MinuteBook.ReadingsOf(snapshot)));
    }

    /// <summary>The overlay's tick: a minute the clock has left is written though no reading came, as after a sleep.</summary>
    public void Tick() => Hand(_ready ? _book.Tick() : null);

    /// <summary>Writes the minute in progress and waits for every write, as the overlay ends, at sign-out and shutdown too.</summary>
    public async ValueTask DisposeAsync()
    {
        Hand(_ready ? _book.End() : null);
        _work.Writer.TryComplete();
#pragma warning disable VSTHRD003 // The writing task is this recorder's own, started in its constructor, and ends once its queue is complete.
        await _writing.ConfigureAwait(false);
#pragma warning restore VSTHRD003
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
                else if (_store.ClearedAt() is not { } cleared || minute.Start >= cleared)
                {
                    _store.AppendMinute(minute, _session, _file);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                WriteFailed(_log, ex);
            }
        }
    }
}
