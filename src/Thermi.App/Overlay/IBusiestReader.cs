using Thermi.Core.Tray;

namespace Thermi.App.Overlay;

/// <summary>An OS's reader of what is busiest on the CPU and on the GPU, which <see cref="BusiestSampler"/> reads.</summary>
internal interface IBusiestReader : IDisposable
{
    /// <summary>What was busiest since the last read; null on the first, which only sets where the rates start from.</summary>
    Busiest? Read();
}
