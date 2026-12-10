using System.Runtime.CompilerServices;
using Thermi.Sensors.Linux.Fans;

namespace Thermi.Linux.Tests.Acceptance;

public sealed partial class FanControlTests
{
    // The fans' thread steps each second of the clock; steps that fail for 5 s give every fan back, steps that complete
    // again hold every fan again, the ones found in their manual mode too, and the service's failure gives them back for good.
    private static async Task FailedAsync(Steps run, CancellationToken cancel)
    {
        using var fans = run.Control();
        using var stepped = new SemaphoreSlim(0);
        using var advanced = new SemaphoreSlim(0);
        using var gaveUp = new SemaphoreSlim(0);
        var failing = new StrongBox<bool>();
        var wait = new StrongBox<int>();
        using (new FanLoop(run.Time, () => Step(fans, failing, stepped, advanced, wait), _ => stepped.Release(), () => { fans.Unstepped(); gaveUp.Release(); }))
        {
            // A step waiting for the next second is let go at the end, a failed assert's too, before the loop's handles go.
            void Advanced()
            {
                if (Interlocked.Exchange(ref wait.Value, 0) == 1)
                {
                    advanced.Release();
                }
            }

            async Task Seconds(int count, string? until = null)
            {
                for (var second = 0; second < count && run.Modes() != until; second++)
                {
                    run.Time.Advance(TimeSpan.FromSeconds(1));
                    Advanced();
                    Assert.True(await stepped.WaitAsync(Bound.Line, cancel));
                }
            }

            try
            {
                await Seconds(30, Held);
                Assert.Equal(Held, run.Modes());
                failing.Value = true;
                await Seconds((int)FanLoop.Silence.TotalSeconds + 1);
                Assert.True(await gaveUp.WaitAsync(Bound.Line, cancel));
                Assert.Equal(Back, run.Modes());
                failing.Value = false;
                await Seconds(30, Held);
                Assert.Equal(Held, run.Modes());
            }
            finally
            {
                Advanced();
            }
        }

        fans.Failed(new InvalidOperationException("A test's failure."));
        Assert.Equal(Back, run.Modes());
        run.Seconds(fans, 2);
        Assert.Equal(Back, run.Modes());
    }

    // A step that completes returns only once the test's clock moved on, as a slow runner's thread may.
    private static void Step(FanControl fans, StrongBox<bool> failing, SemaphoreSlim stepped, SemaphoreSlim advanced, StrongBox<int> wait)
    {
        if (Volatile.Read(ref failing.Value))
        {
            throw new IOException("A test's failing second.");
        }

        fans.Step();
        Volatile.Write(ref wait.Value, 1);
        stepped.Release();
        _ = advanced.Wait(Bound.Line);
    }
}
