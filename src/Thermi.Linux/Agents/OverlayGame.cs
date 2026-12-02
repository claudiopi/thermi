using Microsoft.Extensions.Logging;
using Thermi.App.Sensors;
using Thermi.Linux.Desktop;
using Thermi.Linux.Gnome;
using Thermi.Linux.Overlay;
using Thermi.Linux.Sensors;

namespace Thermi.Linux.Agents;

/// <summary>
/// The sensors as the settings window and <c>thermi-cli</c> read them, FPS of the game the running overlay picked: on Linux
/// only the overlay may ask the desktop which window is in front. With no overlay running, or one of a version before,
/// no game is in front.
/// </summary>
internal static class OverlayGame
{
    public static GameFeed Feed(TimeProvider time, ILogger log) => new(new SocketFeed(time, log)) { Told = Ask };

    private static int? Ask() =>
        SessionBus.Call(ShellLink.Name, OverlayObject.Path, OverlayObject.Name, OverlayObject.Game) is { } answer
        && answer.GetChildValue(0).GetInt32() is > 0 and var game
            ? game
            : null;
}
