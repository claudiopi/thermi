using Thermi.Sensors.Linux.Kernel;

namespace Thermi.Linux.Tests.Readers;

/// <summary>
/// A kernel whose files under a folder cost the CPU as a chip's driver may: each read of one spends that time. With a
/// clock, its moment's monotonic seconds are the clock's, for a tree whose recorded seconds do not move.
/// </summary>
internal sealed class Costing(IKernel kernel, string costly, TimeSpan each, Func<double>? clock = null) : IKernel
{
    private TimeSpan _spent;

    public string? Read(string path)
    {
        if (path.StartsWith(costly, StringComparison.Ordinal))
        {
            _spent += each;
        }

        return kernel.Read(path);
    }

    public IReadOnlyList<string> List(string folder) => kernel.List(folder);

    public string? Resolve(string path) => kernel.Resolve(path);

    public Moment? Now() => clock is null ? kernel.Now() : kernel.Now() is { } moment
        ? moment with { Elapsed = clock() }
        : new Moment(clock(), DateTimeOffset.UnixEpoch, null);

    public IReadOnlyList<GpuAnswer>? Nvml() => kernel.Nvml();

    public void LetGoOfNvml() => kernel.LetGoOfNvml();

    public void Next() => kernel.Next();

    public TimeSpan Spent() => _spent;
}
