namespace Thermi.Tests.Shared;

/// <summary>
/// What a test's spinner does, a program of its own that the busiest processes list first by CPU: it spins one core until
/// its input ends, and answers each line it reads once it has used one more second of CPU, however long that takes, so a
/// test measures a second of its CPU whatever the runner's load.
/// </summary>
internal static class SpinLoop
{
    /// <summary>What the spinner answers once it has used the second a line asked.</summary>
    public const string Spun = "spun";

    public static void Run(TextReader input, TextWriter output)
    {
        using var spun = new SemaphoreSlim(0);
        var until = long.MaxValue;
        var spinning = true;
        var core = new Thread(() =>
        {
            while (Volatile.Read(ref spinning))
            {
                Thread.SpinWait(1000);
                if (Environment.CpuUsage.TotalTime.Ticks >= Interlocked.Read(ref until))
                {
                    Interlocked.Exchange(ref until, long.MaxValue);
                    spun.Release();
                }
            }
        })
        { IsBackground = true };
        core.Start();
        while (input.ReadLine() is not null)
        {
            Interlocked.Exchange(ref until, (Environment.CpuUsage.TotalTime + TimeSpan.FromSeconds(1)).Ticks);
            spun.Wait();
            output.WriteLine(Spun);
            output.Flush();
        }

        Volatile.Write(ref spinning, false);
        core.Join();
    }
}
