using Thermi.Core.Sensors.Children;

namespace Thermi.Sensors.Windows.Fans;

/// <summary>
/// The GPUs' coolers as the host reaches them, through the GPUs' child (docs/adr/0044-fans-are-set-by-the-sensor-service-within-limits-it-keeps.md):
/// its <see cref="Children.ChildHost"/>, or in tests one over fake cards.
/// </summary>
internal interface IGpuCoolers
{
    /// <summary>The coolers the child now read says it can set; none while it has not stopped the library's NVIDIA loop.</summary>
    IReadOnlyList<CoolerOffer> Coolers { get; }

    /// <summary>Tells the child every held cooler's duty: one it holds that is not among them goes back to its card's own mode.</summary>
    void Send(IReadOnlyDictionary<string, double> duties);
}
