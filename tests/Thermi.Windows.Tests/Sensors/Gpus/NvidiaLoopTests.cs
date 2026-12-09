extern alias sensors;

using System.Reflection;
using System.Runtime.CompilerServices;
using LibreHardwareMonitor.Hardware;
using Microsoft.Extensions.Time.Testing;
using sensors::Thermi.Sensors.Windows.Children;
using sensors::Thermi.Sensors.Windows.Gpus;
using Thermi.Core.Sensors.Children;

namespace Thermi.Windows.Tests.Sensors.Gpus;

/// <summary>
/// The library's NVIDIA loop, which the GPUs' process stops once it opened the GPUs, and waits for, so it closes and adds
/// no GPU under them (docs/adr/0045-librehardwaremonitor-0-9-7-from-its-preview.md).
/// </summary>
public sealed class NvidiaLoopTests
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    private static readonly Type Group = typeof(Computer).Assembly.GetType("LibreHardwareMonitor.Hardware.Gpu.NvidiaGroup", throwOnError: true)!;

    // The library this build ships: its NVIDIA group, as no card is here, with its loop as the library runs it, ending once
    // its token is cancelled, or one that runs on past the wait; a group whose token or loop is gone, as a later library
    // would leave it; and a computer that opened no group, whose loop there is none to stop.
    [Theory] // Rows: each a state the loop's members may be in, and a computer of no group
    [InlineData("ends", true)]
    [InlineData("runs on", false)]
    [InlineData("no token", false)]
    [InlineData("no loop", false)]
    [InlineData("no group", true)]
    public async Task TheGpusProcessStopsTheNvidiaLoopAndWaitsForIt(string loop, bool stopped)
    {
        var clock = new FakeTimeProvider();
        using var token = new CancellationTokenSource();
        var group = RuntimeHelpers.GetUninitializedObject(Group);
        Field("_cancellationTokenSource").SetValue(group, loop == "no token" ? null : token);
        Field("_monitorTask").SetValue(group, loop switch
        {
            "ends" => Task.Delay(Timeout.InfiniteTimeSpan, clock, token.Token),
            "runs on" => new TaskCompletionSource().Task,
            _ => null,
        });

        var stop = loop == "no group" ? NvidiaLoop.StopAsync(new Computer(), clock) : NvidiaLoop.StopAsync(group, clock);
        clock.Advance(NvidiaLoop.Patience);

        Assert.Equal(stopped, await stop);
        Assert.Equal(loop is "ends" or "runs on", token.IsCancellationRequested);
    }

    // A GPUs' process whose first line does not say it stopped its loop: the host says so once, and tells it to whatever
    // would control the GPUs' fans; one that stopped it says nothing. The CPU's host never asks.
    [Theory]
    [InlineData("GPUs", true)]
    [InlineData("GPUs", false)]
    [InlineData("CPU", false)]
    public async Task AHostSaysOnceThatTheNvidiaLoopRunsOn(string kind, bool stopped)
    {
        var said = new List<string>();
        Action<IChild, ChildLine>? heard = null;
        using var child = new Child();
        var command = kind == "GPUs" ? ChildCommand.Gpus : ChildCommand.Cpu;
        var logs = new ChildLogs(_ => { }, said.Add, (_, _, _) => { });
        using var host = new ChildHost(new FakeTimeProvider(), command, (line, _) => { heard = line; return child; }, logs);

        var begun = host.BeginAsync();
        heard!(child, new ChildLine([]) { NvidiaLoopStopped = stopped });
        heard(child, new ChildLine([]) { NvidiaLoopStopped = stopped });
        await begun;
        host.End();

        Assert.Equal((stopped, stopped || kind == "CPU" ? 0 : 1), (host.NvidiaLoopStopped, said.Count));
    }

    private static FieldInfo Field(string name) => Group.GetField(name, Private) ?? throw new MissingFieldException(Group.Name, name);

    private sealed class Child : IChild
    {
        public int Id => 1;

        public int? Exit => null;

        public void Close()
        {
        }

        public void Kill()
        {
        }

        public void Dispose()
        {
        }
    }
}
