using System.Diagnostics;
using System.Security.Cryptography;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using Thermi.App.SettingsFile;
using Thermi.Core.Archive;
using Thermi.Core.Games;
using Thermi.Core.Sensors;
using Thermi.Core.Settings;

namespace Thermi.App.Archive;

/// <summary>
/// What the overlay feeds the archive (<c>docs/adr/0031-the-history-is-the-persons-own.md</c>): each reading and tick, from
/// any thread, which only add to the minute in progress, and the minutes they close, which a task of its own appends, so a
/// slow disk never holds a paint or a reading. As the recording starts and each hour, the same task rolls hours up and drops old
/// files, with the history on or off. Beside the minutes it keeps the game's session, which it appends as it ends.
/// </summary>
internal sealed partial class ArchiveRecorder : IAsyncDisposable
{
    private static readonly TimeSpan Maintained = TimeSpan.FromHours(1);

    private readonly ArchiveStore _store;
    private readonly TimeProvider _time;
    private readonly ILogger _log;
    private readonly MinuteBook _book;
    private readonly GameBook _games;

    // Read by the task, and by the end of a session, which writes what the task has not taken yet.
    private readonly Channel<Work?> _work = Channel.CreateUnbounded<Work?>();
    private readonly string _session = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(4));
    private readonly SessionFile _file = new();
    private readonly Task _writing;
    private readonly bool _raised;

    // The session's file is written by the task, and by the end of a session on the loop, never both at once.
    private readonly Lock _writes = new();

    // The minute in progress, which a reading and a tick may reach from threads of their own.
    private readonly Lock _minute = new();

    // On the clock's timestamp, which a clock set back leaves alone.
    private long _maintained;

    // Under _writes: whether the folder was found the person's own. A write that fails makes the folder be found again before
    // the next, as one deleted meanwhile; while it is not, each minute looks again, so an error as a session starts loses only
    // the minutes until it clears.
    private bool _ready;

    private bool _failing;

    public ArchiveRecorder(ArchiveStore store, TimeProvider time, ILogger log, bool raised)
    {
        (_store, _time, _log, _raised) = (store, time, log, raised);
        _book = new MinuteBook(time);
        _games = new GameBook(time);
        _ready = ArchiveFolder.Ready(store.Folder, raised);
        if (!_ready)
        {
            NotReady(_log, store.Folder);
            _failing = true;
        }

        _maintained = time.GetTimestamp();
        _writing = Task.Run(WriteAsync);
        _work.Writer.TryWrite(null);
    }

    /// <summary>The game picked as each reading comes, or null for none: none unless the host tells it.</summary>
    public Func<PlayedGame?> Played { get; set; } = () => null;

    /// <summary>Whether a process still runs, asked of a game's only while it is no game.</summary>
    public Func<int, bool> Runs { get; set; } = Running;

    public static ArchiveRecorder ForPerson(TimeProvider time, ILoggerFactory logs) =>
        new(new ArchiveStore(ArchiveFolder.Default, time), time, logs.CreateLogger<ArchiveRecorder>(), Environment.IsPrivilegedProcess);

    /// <summary>
    /// One reading of the overlay's, with the settings it showed it by: nothing is kept while the history is off, or while
    /// the settings are not known, <paramref name="config"/> null, as before the file is first read or while it is broken.
    /// </summary>
    public void Record(ThermiConfig? config, Snapshot? snapshot)
    {
        lock (_minute)
        {
            if (config is not { History: HistoryMode.On })
            {
                _book.Forget();
                _games.Forget();
                Hand(null);
                return;
            }

            if (snapshot is null)
            {
                Hand(_book.Tick());
                HandSession(_games.Tick(Runs));
                return;
            }

            var readings = MinuteBook.ReadingsOf(snapshot).ToList();
            Hand(_book.Add(readings));
            HandSession(_games.Add(Played(), readings, Runs));
        }
    }

    /// <summary>One reading, with the settings as the overlay holds them, known once read and while they hold no problem.</summary>
    public void Record(Settings settings, Snapshot? snapshot) =>
        Record(settings.Loaded && settings.Problem is null ? settings.Config : null, snapshot);

    /// <summary>The overlay's tick: a minute the clock has left is written though no reading came, as after a sleep.</summary>
    public void Tick()
    {
        lock (_minute)
        {
            Hand(_book.Tick());
            HandSession(_games.Tick(Runs));
        }
    }

    /// <summary>
    /// Writes the minutes the task has not taken yet and the minute in progress at once, on the caller's thread, as Windows
    /// ends the session: the process is ended as soon as the overlay's loop answers, with no time for the task.
    /// </summary>
    public void End()
    {
        ArchiveRecord? minute;
        GameSession? session;
        lock (_minute)
        {
            (minute, session) = (_book.End(), _games.End());
        }

        lock (_writes)
        {
            AppendQueued();

            // Apart, so a minute the disk refuses keeps the session that ends with thermi, the way most sessions end.
            Guarded(() => Append(new Work(minute, null)));
            Guarded(() => Append(new Work(null, session)));
        }
    }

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

    [LoggerMessage(Level = LogLevel.Warning, Message = "The history could not write a minute or keep its files")]
    private static partial void WriteFailed(ILogger logger, Exception exception);

    private void HandSession(GameSession? session)
    {
        if (session is not null && !_work.Writer.TryWrite(new Work(null, session)))
        {
            AppendAfterQueued(new Work(null, session));
        }
    }

    private void Hand(ArchiveRecord? minute)
    {
        // Once the recording ends the task takes nothing: a tick in flight as it does writes the minute it closed itself.
        if (minute is not null && !_work.Writer.TryWrite(new Work(minute, null)))
        {
            AppendAfterQueued(new Work(minute, null));
        }

        if (_time.GetElapsedTime(_maintained) >= Maintained)
        {
            _maintained = _time.GetTimestamp();
            _work.Writer.TryWrite(null);
        }
    }

    // Once the queue is complete the task may still hold older minutes in it: they go first, so none lands after a newer one.
    private void AppendAfterQueued(Work work)
    {
        lock (_writes)
        {
            AppendQueued();
            Guarded(() => Append(work));
        }
    }

    // Under _writes: every minute and session still queued, in order, leaving out the upkeep.
    private void AppendQueued()
    {
        while (_work.Reader.TryRead(out var queued))
        {
            if (queued is { } work)
            {
                Guarded(() => Append(work));
            }
        }
    }

    // A null is the hourly roll-up and drop; anything else, a minute to append, unless a clear came after it began.
    private async Task WriteAsync()
    {
        while (await _work.Reader.WaitToReadAsync().ConfigureAwait(false))
        {
            if (!AppendNext())
            {
                await GuardedAsync(MaintainAsync).ConfigureAwait(false);
            }
        }
    }

    // Gives false for the upkeep. Read and append under one lock: the end of a session finds each minute queued or on disk, never one the task holds,
    // which it would write after the newer minute in progress, or not at all should the process end first.
    private bool AppendNext()
    {
        lock (_writes)
        {
            if (!_work.Reader.TryRead(out var work))
            {
                return true;
            }

            if (work is not { } written)
            {
                return false;
            }

            Guarded(() => Append(written));
            return true;
        }
    }

    private async Task MaintainAsync()
    {
        if (Ready())
        {
            // The drops run though a roll-up failed, which is logged, so a file that refuses it never keeps the old ones for good.
            await _store.UnderLockAsync(
                () =>
                {
                    try
                    {
                        _store.RollUp();
                    }
                    finally
                    {
                        _store.Drop();
                    }
                },
                CancellationToken.None).ConfigureAwait(false);
        }
    }

    private bool Ready()
    {
        lock (_writes)
        {
            _ready = _ready || ArchiveFolder.Ready(_store.Folder, _raised);
            return _ready;
        }
    }

    private void Append(Work work)
    {
        if (work is not ({ Minute: not null } or { Session: not null }))
        {
            return;
        }

        lock (_writes)
        {
            if (!Ready())
            {
                throw new IOException($"{_store.Folder} is not the person's own folder.");
            }

            try
            {
                var cleared = _store.ClearedAt() ?? DateTimeOffset.MinValue;
                if (work.Minute is { } minute && minute.Start >= cleared)
                {
                    _store.AppendMinute(minute, _session, _file);
                }

                if (work.Session is { } session && session.Start >= cleared)
                {
                    GameFiles.Append(_store.Folder, session);
                }
            }
            catch
            {
                _ready = false;
                throw;
            }
        }
    }

    // Whatever a minute or the upkeep throws, as a file a person or a program made there, ends neither the task nor the
    // recording: it is logged once, and the next minute tries again.
    private void Guarded(Action work)
    {
        try
        {
            work();
            _failing = false;
        }
#pragma warning disable CA1031 // A failed minute ends no recording: it is logged once, and the next tries again.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            Failed(ex);
        }
    }

    // A process the OS no longer lists, or one it will not tell of, has ended as far as a game's session goes.
    private static bool Running(int process)
    {
        try
        {
            using var running = Process.GetProcessById(process);
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return false;
        }
    }

    private async Task GuardedAsync(Func<Task> work)
    {
        try
        {
            await work().ConfigureAwait(false);
        }
#pragma warning disable CA1031 // A failed upkeep ends no recording: it is logged once, and the next hour tries again.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            Failed(ex);
        }
    }

    private void Failed(Exception ex)
    {
        if (!_failing)
        {
            WriteFailed(_log, ex);
        }

        _failing = true;
    }

    // A minute or a session to append; a null in their place in the queue is the hourly upkeep.
    private readonly record struct Work(ArchiveRecord? Minute, GameSession? Session);
}
