using Microsoft.Extensions.Logging;
using Thermi.Core.Sensors;
using Thermi.Sensors.Windows.Children;
using Thermi.Sensors.Windows.Fans.Board;
using Thermi.Sensors.Windows.Pipe;
using Thermi.Sensors.Windows.Service;

namespace Thermi.Sensors.Windows.Fans.Host;

/// <summary>
/// The fans in the machine install's service: <see cref="FanControl"/> over the host's board group, its GPUs' child's
/// coolers and its shared read, its two threads and its pipe, which run while the service does. A source whose library holds no board, as a recording's,
/// runs no fans; and whatever the fans meet, the service and its sensors run on.
/// </summary>
internal static class FanHost
{
    public static FanControl? Open(ISensorSource source, Func<CancellationToken, Task<Snapshot>> read, SensorHostEnvironment environment, ILogger log)
    {
        if (source is not IBoardSource boards)
        {
            return null;
        }

        var parts = new FanParts(
            again => LhmFanBoard.Of(boards.Board(again), boards.LeaveOpen),
            () => new IsaBus(),
            new FansStore(environment.Machine.Root, environment.Machine.Access),
            Boot.Id,
            environment.Time,
            log)
        {
            Read = read,
            Coolers = (source as HostSensorSource)?.Coolers,
        };
        return new FanControl(parts);
    }

    /// <summary>The fans' way back from a crashed run, taken before the first read opens anything else.</summary>
    public static Task StartAsync(FanControl fans, CancellationToken stop) => Safely(fans, () => Task.Run(fans.Start, stop), stop);

    /// <summary>
    /// The fans' threads and their pipe, until <paramref name="stop"/>; the service's stop has given every fan back by then.
    /// The threads outlive a failed pipe, as they try each failure's give-back again until it lands.
    /// </summary>
    public static async Task RunAsync(FanControl fans, TimeProvider time, ILogger log, CancellationToken stop)
    {
        using var loop = new FanLoop(time, fans.Step, fans.Watch, fans.Faulted);
        await Safely(fans, () => new FansPipeServer(fans.Answer, time) { Squatted = log.FansPipeSquatted }.RunAsync(stop), stop);
        try
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, time, stop);
        }
        catch (OperationCanceledException)
        {
            // Stopping is the normal way out.
        }
    }

    private static async Task Safely(FanControl fans, Func<Task> run, CancellationToken stop)
    {
        try
        {
            await run();
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // Stopping is the normal way out.
        }
#pragma warning disable CA1031 // The fans never end the service: whatever they meet gives every fan back, and the sensors run on.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            fans.Failed(ex);
        }
    }
}
