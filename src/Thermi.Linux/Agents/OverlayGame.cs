using Microsoft.Extensions.Logging;
using Thermi.App.Sensors;
using Thermi.Core.Frames;
using Thermi.Linux.Desktop;
using Thermi.Linux.Gnome;
using Thermi.Linux.Overlay;
using Thermi.Linux.Sensors;

namespace Thermi.Linux.Agents;

/// <summary>
/// The sensors of <c>thermi-cli</c>, with the game the running overlay picked, as only it may ask the desktop which window
/// is in front. With no overlay, or one of a version before, no game is in front.
/// </summary>
internal static class OverlayGame
{
    // The one cause the overlay may answer below 0, as GameFeed.Answer says it: any other is no overlay's.
    private const int SignInAgain = -(int)FrameBlock.SignInAgain;

    /// <summary>Reads once, and so waits for the overlay's answer.</summary>
    public static GameFeed Feed(TimeProvider time, ILogger log) => new(new SocketFeed(time, log)) { Told = Ask };

    /// <summary>
    /// The game in the overlay's answer to its <c>Game</c> call, or why it reads none; null for none. Any program of the
    /// session may own the name while no overlay runs: only an answer of the method's shape is read.
    /// </summary>
    public static int? Of(GLib.Variant? answer)
    {
        if (answer?.GetTypeString() != "(i)")
        {
            return null;
        }

        using var game = answer.GetChildValue(0);
        return game.GetInt32() is var told && (told > 0 || told == SignInAgain) ? told : null;
    }

    private static int? Ask()
    {
        using var answer = SessionBus.Call(ShellLink.Name, OverlayObject.Path, OverlayObject.Name, OverlayObject.Game);
        return Of(answer);
    }
}
