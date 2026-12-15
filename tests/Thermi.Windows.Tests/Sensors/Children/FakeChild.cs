extern alias sensors;

using Microsoft.Extensions.Time.Testing;
using sensors::Thermi.Sensors.Windows.Children;
using Thermi.Core.Sensors.Children;

namespace Thermi.Windows.Tests.Sensors.Children;

/// <summary>
/// A child on the fake clock, which writes only what its test hands its host. It exits as it is ended; as one held in a
/// driver's call, only 400 s after, with a fault; stuck, on its own past its read limit, as the CPU's child ends itself;
/// or, exiting, a second after its pipe closed, at its next line.
/// </summary>
internal sealed class FakeChild(int id, string kind, FakeTimeProvider clock) : IChild
{
    private readonly long _started = clock.GetTimestamp();
    private long? _ended;
    private long? _closed;

    public int Id { get; } = id;

    public bool Closed => _closed is not null;

    public int? Exit => kind switch
    {
        "stuck" when clock.GetElapsedTime(_started) >= TimeSpan.FromSeconds(61) => ChildExits.Stuck,
        "exiting" when _closed is { } closed && clock.GetElapsedTime(closed) >= TimeSpan.FromSeconds(1) => ChildExits.Ended,
        _ when _ended is null => null,
        "held" => clock.GetElapsedTime(_ended.Value) >= TimeSpan.FromSeconds(400) ? unchecked((int)0xC0000005) : null,
        _ => ChildExits.Ended,
    };

    public void Close() => _closed ??= clock.GetTimestamp();

    public void Kill() => _ended ??= clock.GetTimestamp();

    public void Dispose()
    {
    }
}
