namespace Thermi.Windows.Tests.Acceptance;

// Another program on the board's bus: while it holds it, the service writes nothing and says so.
public sealed partial class FanControlTests
{
    // Each step waits the bus's 2 s and writes nothing, said once; once the bus is let go, the next step holds the fans.
    private static void BusHeld(Pc pc)
    {
        using (new Squatter(pc.Bus))
        {
            pc.Seconds(2);
            Assert.Equal<double?>([null, null], [pc.Duty(1), pc.Duty(2)]);
            Assert.Single(pc.Log.Entries, entry => entry.Event == "BusHeld");
        }

        pc.Seconds(1);
        Assert.Equal<double?>([60, 60], [pc.Duty(1), pc.Duty(2)]);
    }

    // The stop gives nothing back and the library's close restores nothing, both fans left at 60 %, marked; the next run opens
    // nothing while the bus is held, and once it is let go finds the chip and runs both at 100 % before their choices.
    private static void BusyAtStopAndStart(Pc pc)
    {
        pc.Seconds(3);
        using (new Squatter(pc.Bus))
        {
            pc.End();
            Assert.Equal<double?>([60, 60], [pc.Duty(1), pc.Duty(2)]);
            pc.Registers.Order.Clear();
            pc.Run();
            pc.Seconds(1);
            Assert.All(pc.Registers.Order, each => Assert.Equal("read", each));
        }

        pc.Seconds(1);
        Assert.Equal(["board", "write 1", "write 2"], pc.Registers.Order.Where(each => each != "read").Take(3));
        Assert.All([1, 2], header => Assert.NotNull(pc.Store.Read()!.Find(pc.Control(header))!.Held));
    }

    // Another program that takes the board's bus and keeps it until the test lets it go.
    private sealed class Squatter : IDisposable
    {
        private readonly ManualResetEventSlim _taken = new();
        private readonly ManualResetEventSlim _letGo = new();
        private readonly Thread _thread;

        public Squatter(string name, TimeSpan? letGoAfter = null)
        {
            _thread = new Thread(() =>
            {
                using var mutex = new Mutex(false, name);
                mutex.WaitOne();
                _taken.Set();
                _letGo.Wait(letGoAfter ?? TimeSpan.FromSeconds(60));
                mutex.ReleaseMutex();
            });
            _thread.Start();
            Assert.True(_taken.Wait(TimeSpan.FromSeconds(10)));
        }

        public void Dispose()
        {
            _letGo.Set();
            Assert.True(_thread.Join(TimeSpan.FromSeconds(10)));
            _taken.Dispose();
            _letGo.Dispose();
        }
    }
}
