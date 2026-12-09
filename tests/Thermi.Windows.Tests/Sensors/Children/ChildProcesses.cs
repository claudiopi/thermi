using System.Diagnostics;
using Windows.Win32;
using Windows.Win32.System.Diagnostics.ToolHelp;
using Windows.Win32.System.Threading;

namespace Thermi.Windows.Tests.Sensors.Children;

/// <summary>
/// What a test does to a child from outside: ends it, waits for its exit and tells when it came, or holds every thread of it,
/// as a game starves it.
/// </summary>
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

    /// <summary>When <paramref name="process"/>, which ended, exited: on Windows' clock, as <see cref="TimeProvider.GetUtcNow"/> reads it.</summary>
    public static DateTimeOffset EndOf(Process process)
    {
        Assert.True(TestPInvoke.GetProcessTimes(process.SafeHandle, out _, out var exit, out _, out _), $"Process {process.Id}'s times could not be read.");
        return DateTimeOffset.FromFileTime(((long)exit.dwHighDateTime << 32) | (uint)exit.dwLowDateTime);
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
