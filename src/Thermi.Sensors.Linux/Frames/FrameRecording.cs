using Thermi.Core.Frames;
using Thermi.Sensors.Linux.Serving;

namespace Thermi.Sensors.Linux.Frames;

/// <summary>
/// <c>--frames</c> on Linux: each present thermi's layer tells the frames' socket for a while, a line of ids and a time
/// each, as Windows records them, so tests replay the same lines. It takes the service's name, so the service is stopped
/// first, and it names no process.
/// </summary>
internal static class FrameRecording
{
    public static async Task<int> RecordAsync(SensorFrames frames, TimeProvider time, TextWriter error, CancellationToken stop)
    {
        var name = LayerFrames.NameFor(console: false)!;
        using var listener = FramesSocket.Listen(name);
        if (listener is null)
        {
            await error.WriteLineAsync($"Another process holds the frames' socket @{name}: stop the thermi-sensors service first.");
            return 1;
        }

        await using var writer = new StreamWriter(frames.File);
        var gate = new Lock();
        using var timed = new CancellationTokenSource(TimeSpan.FromSeconds(frames.Seconds), time);
        using var recording = CancellationTokenSource.CreateLinkedTokenSource(stop, timed.Token);
        await new FramesSocket(listener, time, present =>
        {
            lock (gate)
            {
                writer.WriteLine(PresentJson.Write(present));
            }
        }).RunAsync(recording.Token);
        return 0;
    }
}
