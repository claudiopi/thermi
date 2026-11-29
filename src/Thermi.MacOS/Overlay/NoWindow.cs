using Microsoft.Extensions.Logging;
using Thermi.App.Link;
using Thermi.Core.Messages;
using Thermi.MacOS.Logging;

namespace Thermi.MacOS.Overlay;

/// <summary>
/// The overlay's link with a settings window where this build has none: none runs, none takes a message, and what would
/// open one is logged, so the overlays paint as with the window closed.
/// </summary>
internal sealed class NoWindow(ILogger log) : IWindowChannel
{
    public bool WindowOpen() => false;

    public bool Send(WindowMessage message, bool front) => false;

    public void Open(int overlay, string? item, bool sizeRow, bool welcome) => log.NoWindow(overlay + 1);
}
