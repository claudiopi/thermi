using System.Diagnostics;
using Windows.Win32;
using Windows.Win32.System.Diagnostics.ToolHelp;
using Windows.Win32.System.Threading;

namespace Thermi.Windows.Tests.Sensors.Children;

/// <summary>What a test does to a child from outside: ends it, waits for its exit, or holds every thread of it, as a game starves it.</summary>
internal static class ChildProcesses
{
    public static void End(int id)
    {
        try
        {
            using var process = Process.GetProcessById(id);
            process.Kill();
        }
        catch (ArgumentException)
        {
            // Already gone.
        }
    }

    public static bool Exits(int id, TimeSpan within)
    {
        try
        {
            using var process = Process.GetProcessById(id);
            return process.WaitForExit(within);
        }
        catch (ArgumentException)
        {
            return true;
        }
    }

    /// <summary>Every thread of the process suspended until the answer is disposed, which lets each go.</summary>
    public static IDisposable Held(int id)
    {
        var threads = Threads(id);
        // A thread that exited since the snapshot, as an idle pool thread may, needs no holding; the process's own cannot have.
        var held = threads.Count(thread => !thread.IsInvalid && TestPInvoke.SuspendThread(thread) != uint.MaxValue);
        Assert.True(held > 0, $"None of the {threads.Count} threads of process {id} was suspended.");
        return new Letting(threads);
    }

    private static unsafe List<Microsoft.Win32.SafeHandles.SafeFileHandle> Threads(int id)
    {
        var threads = new List<Microsoft.Win32.SafeHandles.SafeFileHandle>();
        var snapshot = TestPInvoke.CreateToolhelp32Snapshot(CREATE_TOOLHELP_SNAPSHOT_FLAGS.TH32CS_SNAPTHREAD, 0);
        try
        {
            var entry = new THREADENTRY32 { dwSize = (uint)sizeof(THREADENTRY32) };
            for (var more = TestPInvoke.Thread32First(snapshot, &entry); more; more = TestPInvoke.Thread32Next(snapshot, &entry))
            {
                if (entry.th32OwnerProcessID == id)
                {
                    threads.Add(TestPInvoke.OpenThread_SafeHandle(THREAD_ACCESS_RIGHTS.THREAD_SUSPEND_RESUME, false, entry.th32ThreadID));
                }
            }

            return threads;
        }
        finally
        {
            TestPInvoke.CloseHandle(snapshot);
        }
    }

    private sealed class Letting(List<Microsoft.Win32.SafeHandles.SafeFileHandle> threads) : IDisposable
    {
        public void Dispose()
        {
            foreach (var thread in threads)
            {
                _ = TestPInvoke.ResumeThread(thread);
                thread.Dispose();
            }
        }
    }
}

/// <summary>A line a second to every child fed, as a child's own devices would come, until the test is done.</summary>
internal sealed class ChildFeed
{
    private readonly List<TestChild> _fed = [];

    public async Task RunAsync(CancellationToken stop)
    {
        // As fast as a child takes signals, a line a second: each line is stamped as the child writes it.
        using var tick = new PeriodicTimer(TimeSpan.FromSeconds(1), TimeProvider.System);
        try
        {
            while (await tick.WaitForNextTickAsync(stop))
            {
                lock (_fed)
                {
                    _fed.ForEach(child => child.Tell("line"));
                }
            }
        }
        catch (OperationCanceledException)
        {
            // The test is done.
        }
    }

    public void Feed(TestChild child)
    {
        lock (_fed)
        {
            _fed.Add(child);
        }
    }

    public void Unfeed(TestChild child)
    {
        lock (_fed)
        {
            _fed.Remove(child);
        }
    }
}
