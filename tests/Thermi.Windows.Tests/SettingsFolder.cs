using System.Collections.Concurrent;
using Microsoft.Extensions.Time.Testing;
using Thermi.App.SettingsFile;
using Thermi.Core.Editing;
using Thermi.Core.Settings;

namespace Thermi.Windows.Tests;

/// <summary>
/// A settings file of the test's own under the test output, its stores and settings, and a fake clock to step them by;
/// both test projects build it, and the Windows tests open a window on it (<c>SettingsWindows.cs</c>).
/// </summary>
internal sealed class SettingsFolder : IDisposable
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    private readonly string _folder = Path.Combine(AppContext.BaseDirectory, "settings-files", Guid.NewGuid().ToString("N"));

    public SettingsFolder()
    {
        Directory.CreateDirectory(_folder);
    }

    /// <summary>When every folder's clock starts.</summary>
    public static DateTimeOffset Started { get; } = new(2026, 11, 22, 15, 30, 45, TimeSpan.Zero);

    public FakeTimeProvider Clock { get; } = new(Started);

    public string File => Path.Combine(_folder, "config.json");

    public string LockPath => ConfigStore.LockPathOf(File);

    /// <summary>An environment that gives a thermi process a profile under this folder, never the user's settings or logs.</summary>
    public IReadOnlyDictionary<string, string> Profile => new Dictionary<string, string>
    {
        ["APPDATA"] = Path.Combine(_folder, "roaming"),
        ["LOCALAPPDATA"] = Path.Combine(_folder, "local"),
    };

    /// <summary>What the settings and their watchers logged.</summary>
    public ListLogger Log { get; } = new();

    /// <summary>The folder's files but the settings' lock, which stays once a writer made it.</summary>
    public IEnumerable<string> Files =>
        Directory.EnumerateFiles(_folder).Select(Path.GetFileName).OfType<string>().Where(name => name != Path.GetFileName(LockPath));

    public static string Sized(double size) => ThermiConfigJson.Write(OverlayEdits.SetSize(new ThermiConfig(), 0, size).Config);

    public ConfigStore Store() => new(File, Clock, installed: () => true);

    /// <summary>Settings on the fake clock, or on <paramref name="time"/> when given, which steps with it.</summary>
    public Settings Settings(TimeProvider? time = null) => new(Store(), time ?? Clock, Log);

    public async Task<Settings> LoadedAsync(TimeProvider? time = null)
    {
        var settings = Settings(time);
        await Settled(settings.SyncAsync);
        return settings;
    }

    /// <summary>The settings of <paramref name="config"/>, written to the file and read back.</summary>
    public Task<Settings> LoadedAsync(ThermiConfig config)
    {
        Write(ThermiConfigJson.Write(config));
        return LoadedAsync();
    }

    public void Write(string text) => System.IO.File.WriteAllText(File, text);

    /// <summary>The file as written so far, or null while a write moves it into place.</summary>
    public string? Written()
    {
        try
        {
            return Text();
        }
        catch (IOException)
        {
            return null;
        }
    }

    public string Text() => System.IO.File.ReadAllText(File);

    /// <summary>
    /// The file held open for <paramref name="span"/> of real time, as an antivirus holds a file it scans: no write replaces
    /// it meanwhile, however far the fake clock steps.
    /// </summary>
    public IDisposable Scanned(TimeSpan span) => new Scan(File, span);

    public ThermiConfig Read() => ThermiConfigJson.Read(Text()).Config;

    /// <summary>The settings as written so far, or null while a write moves the file into place.</summary>
    public ThermiConfig? WrittenSettings() => Written() is { } text ? ThermiConfigJson.Read(text).Config : null;

    /// <summary>Starts the work, and steps the clock a poll at a time, past any retry and the lock's timeout, until it ends.</summary>
    public Task<T> Settled<T>(Func<Task<T>> start)
    {
        var task = start();
        RunOut(task);
        return task;
    }

    public Task Settled(Func<Task> start)
    {
        var task = start();
        RunOut(task);
        return task;
    }

    /// <summary>
    /// Steps the clock a poll at a time, at most 100 times, until <paramref name="task"/> has ended: for work this thread
    /// drives alone, which the caller then awaits.
    /// </summary>
    public void RunOut(Task task)
    {
        for (var step = 0; !task.IsCompleted && step < 100; step++)
        {
            Clock.Advance(ConfigStore.Poll);
        }
    }

    /// <summary>
    /// Steps the clock, with a moment of real time between steps for work that waits on another thread, while
    /// <paramref name="task"/> runs; the caller then awaits it. The steps alone outrun such work, as a sync that waits its
    /// turn behind the throttle's, and would leave it unfinished while the test reads what it was to write. No step is
    /// taken while a writer of this process holds the file's lock: one the PC held back mid-write would have the clock
    /// run another writer out of its wait for it. A <see cref="LockHolder"/>, which stands for another process, is
    /// waited out as the clock moves.
    /// </summary>
    public async Task StepWhileAsync(Task task)
    {
        var start = TimeProvider.System.GetTimestamp();
        for (var step = 0; !task.IsCompleted && step < 2000 && TimeProvider.System.GetElapsedTime(start) < Patience;)
        {
            if (Free() || LockHolder.Holds(LockPath))
            {
                Clock.Advance(TimeSpan.FromMilliseconds(100));
                step++;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(2), TimeProvider.System);
        }
    }

    // Taken and given back at once.
    private bool Free()
    {
        using var probe = ConfigStore.TakeLock(LockPath);
        return probe is not null;
    }

    /// <summary>Steps the clock a poll at a time for <paramref name="span"/>.</summary>
    public void Pass(TimeSpan span)
    {
        for (var passed = TimeSpan.Zero; passed < span; passed += ConfigStore.Poll)
        {
            Clock.Advance(ConfigStore.Poll);
        }
    }

    public void Dispose()
    {
        Directory.Delete(_folder, recursive: true);
    }

    // Ends when its time is up, or with the test that asked for it, whichever comes first, once: a timer's callback may
    // still run as the timer is let go.
    private sealed class Scan : IDisposable
    {
        private readonly FileStream _file;
        private readonly ITimer _done;
        private int _ended;

        public Scan(string path, TimeSpan span)
        {
            _file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            _done = TimeProvider.System.CreateTimer(_ => End(), null, span, Timeout.InfiniteTimeSpan);
        }

        public void Dispose()
        {
            _done.Dispose();
            End();
        }

        private void End()
        {
            if (Interlocked.Exchange(ref _ended, 1) == 0)
            {
                _file.Dispose();
            }
        }
    }
}

/// <summary>
/// Another process holding a named mutex, on a thread of its own as another process would: a mutex is the thread's that
/// took it, and the test's own thread would take it again.
/// </summary>
internal sealed class MutexHolder : IDisposable
{
    private readonly ManualResetEventSlim _taken = new();
    private readonly ManualResetEventSlim _release = new();
    private readonly Thread _thread;
    private volatile bool _crash;

    private MutexHolder(string name)
    {
        _thread = new Thread(() =>
        {
            using var mutex = new Mutex(initiallyOwned: false, name);
            mutex.WaitOne();
            _taken.Set();
            _release.Wait();
            if (!_crash)
            {
                mutex.ReleaseMutex();
            }
        });
        _thread.Start();
        _taken.Wait();
    }

    public static MutexHolder Holding(string name) => new(name);

    /// <summary>Ends the holder without releasing the mutex, as a process that crashes: its handle closes with it.</summary>
    public void Crash()
    {
        _crash = true;
        Release();
    }

    public void Release()
    {
        _release.Set();
        _thread.Join();
    }

    public void Dispose()
    {
        Release();
        _taken.Dispose();
        _release.Dispose();
    }
}

/// <summary>Another writer holding the settings file's lock, as another process would: the OS keeps every other open out, this process's too.</summary>
internal sealed class LockHolder : IDisposable
{
    private static readonly ConcurrentDictionary<string, int> Held = new(StringComparer.Ordinal);

    private readonly string _path;
    private FileStream? _lock;

    private LockHolder(string path)
    {
        _lock = ConfigStore.TakeLock(path) ?? throw new InvalidOperationException($"Another holds {path}.");
        _path = path;
        Held.AddOrUpdate(path, 1, (_, holders) => holders + 1);
    }

    public static bool Holds(string path) => Held.TryGetValue(path, out var holders) && holders > 0;

    public static LockHolder Holding(string path) => new(path);

    public void Release()
    {
        if (Interlocked.Exchange(ref _lock, null) is { } held)
        {
            held.Dispose();
            Held.AddOrUpdate(_path, 0, (_, holders) => holders - 1);
        }
    }

    public void Dispose() => Release();
}
