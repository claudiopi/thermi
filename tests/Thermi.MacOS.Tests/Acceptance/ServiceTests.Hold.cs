extern alias sensors;

using Thermi.Core.Pipe;
using Thermi.Core.Sensors;
using SocketServer = sensors::Thermi.Sensors.Linux.Serving.SocketServer;

namespace Thermi.MacOS.Tests.Acceptance;

/// <summary>The service's socket while an update check holds it up.</summary>
public sealed partial class ServiceTests
{
    // An update check holds the service up with no client, and once it lets go the service waits out the whole of its
    // idle time, as after a client left, before it ends; a hold counted as idle would end it as the hold let go.
    [Fact(Timeout = Bound.Test)]
    public async Task AHoldCountsNoIdleTime()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var session = new OwnSession();
        var time = TimeProvider.System;
        var held = TimeSpan.FromSeconds(5);
        using var listener = SocketServer.Listen(Path.Combine(Path.GetDirectoryName(session.Socket)!, "held.sock"));
        using var broadcast = new SnapshotBroadcast(_ => Task.FromResult(new Snapshot([])), time);
        var started = time.GetTimestamp();

        await new SocketServer(listener, broadcast, time).RunAsync(idles: true, () => time.GetElapsedTime(started) < held, cancel);

        // The hold is seen once a second, so the wait starts within a second of its end.
        var ran = time.GetElapsedTime(started);
        Assert.True(
            ran >= held + SocketServer.Idle - TimeSpan.FromSeconds(1), $"The service ended {ran.TotalSeconds:0.0} s in, {held.TotalSeconds} s of them held.");
    }
}
