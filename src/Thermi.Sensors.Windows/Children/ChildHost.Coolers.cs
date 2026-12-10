using System.Buffers;
using Thermi.Core.Sensors.Children;
using Thermi.Sensors.Windows.Fans;

namespace Thermi.Sensors.Windows.Children;

/// <summary>
/// The GPUs' coolers through the child read (docs/adr/0044-fans-are-set-by-the-sensor-service-within-limits-it-keeps.md):
/// those its last line offers, and each held one's duty written on its own pipe. A child that replaces it gets the duties
/// from its first line on, as the one it replaces gives its coolers back once its pipes close.
/// </summary>
internal sealed partial class ChildHost : IGpuCoolers
{
    /// <summary>None while the child has not stopped the library's NVIDIA loop, which would set NVAPI's coolers beside it.</summary>
    public IReadOnlyList<CoolerOffer> Coolers
    {
        get
        {
            var stopped = NvidiaLoopStopped;
            lock (_lock)
            {
                return stopped && _read is not null && _last?.Coolers is { } coolers ? coolers : [];
            }
        }
    }

    public void Send(IReadOnlyDictionary<string, double> duties)
    {
        var line = new ArrayBufferWriter<byte>();
        CoolerLines.WriteLine(new CoolerLine(duties), line);
        lock (_lock)
        {
            _read?.Process.Send(line.WrittenSpan);
        }
    }
}
